# Production rollback — dialysis folder reading, 22 December 2026

Taken before the deploy that keeps every printed dialysis reading when a folder of treatment reports is uploaded, including both 14 December pages. The image below was the running task on ECS before `:latest` moved. Restoring it brings back the earlier reader, which could drop whole dialysis pages and show only a short preview of a folder read.

| | |
| --- | --- |
| Date | 2026-12-22 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/80fc746c8b5d4cc39307ac3b0f52de7c` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261222-pre-folder-dialysis` |
| Image digest | `sha256:faff568503487bdf135ab59352a2ccc8d28c53c4393cd7181ad9f358bdc9a01e` |
| linux/amd64 manifest | `sha256:47e1d069eaaa90d8b923307f7e5f91b804c544cc7c9e91a2312979fd73688ce9` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261222-pre-folder-dialysis"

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
