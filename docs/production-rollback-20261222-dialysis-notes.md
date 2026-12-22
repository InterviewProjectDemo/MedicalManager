# Production rollback — dialysis notes and This computer read, 22 December 2026

Taken before the deploy that reads one This computer file instead of the whole folder, shortens the dialysis photo read, and puts each row's Submitted by name into Notes. The image below was the running task on ECS before `:latest` moved. Restoring it brings back the earlier reader, which could spend a long time on one dialysis photo and leave Notes without the Submitted by name.

| | |
| --- | --- |
| Date | 2026-12-22 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/596655757cf649f4b6a982866715eb15` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261222-pre-dialysis-notes` |
| Image digest | `sha256:b07117586b528f6fb80ea555a8c5591083e28c49b316f0a0a82928b7059e204d` |
| linux/amd64 manifest | `sha256:417d897cbae968860ad4c2ef44f130c938633768cf4d4d5f5c9a6100c3aa5762` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261222-pre-dialysis-notes"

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

Wait until the service rollout is `COMPLETED` and the running task reports `HEALTHY`.
