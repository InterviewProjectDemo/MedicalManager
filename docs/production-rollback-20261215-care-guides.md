# Production rollback — care guides, 15 December 2026

Taken before the deploy that adds doctor and patient visit walkthroughs to AI Chat and puts Notes, Message, Video Visit, After-visit summary, and Referral on the patient menu. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the chat without those visit topics and the patient menu without those links.

| | |
| --- | --- |
| Date | 2026-12-15 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/383ece40e8a643d690e97ded08c3e857` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261215-pre-care-guides` |
| Image digest | `sha256:5f4cddf65475313ad48e9e5b7afa389eb73ae2b1b5554ed12754987ff601848b` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `2ef1fa1` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261215-pre-care-guides"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:5f4cddf65475313ad48e9e5b7afa389eb73ae2b1b5554ed12754987ff601848b`.

The feature commit message is "Let the chat explain doctor and patient visits, and put those pages on the patient menu." To return the git branch to the code that was in production before this deploy, check out `c89dd94`. Leave the backup image in ECR either way. The older image `backup-20261214-pre-speaking-face` is unchanged.
